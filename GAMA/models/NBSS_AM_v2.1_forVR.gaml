/**
* Name: NBSSAM
* Based on the internal empty template. 
* Author: egirot
* Tags: 
* 
*/

/* 
 * to run this version you'll need the following files from the includes folder :
 * output_flow_LT.csv
 * maintenance_programmed.csv
 * 	in the climate folder : 
 * climate_spei.csv
 * weather_input_gama.csv
 * 	in the failures folder : 
 * ext_metric_failures.csv
 * ext_time_failures.csv
*	in the maintenance_practices folder
 * MP_pos_impact.csv
 * MP_neg_impact_seasons.csv

 * 
 * Changes made are : 
 * - grass and shrubs_plants are no longer 2 different agents but one called vegetation_cover
 * - negative impact of maintenance practices if not carried out during targeted seasons as written in MP_Seasons.csv
 * - negative impact of maintenance practices if frequency is too high compared to failure frequency 
 * 
 * TODO :
 * - call R from GAMA for spei calculation  
 * - add randomness in the days of week in which ext_failures are triggered
 */

model NBSSAM

//******************** GLOBAL *****************************************
global control: fsm {

	bool send_message <- false;
	map messages <- [];
	bool do_skip <- false;
	// Equilibrage du score du scenario 1. true : curage +55 et noues 2/3 +50 (score max 100).
	// false : ancien equilibrage, curage +45 et noues 2/3 +40 (score max 90). Reglable dans l'onglet Parametres de vr_xp.
	bool equilibrage_sc1_100 <- true;
	bool launch_sc0 <- false;
	bool launch_sc1 <- false;
	bool launch_sc2 <- false;
	int init_wait <- 0;
	float score <- 0.0;
	//float weight_score <- 0.0;
	string scenario <- "";
	int index_meteo <- 0;
	
	geometry free_space;
	geometry init_free_space <- rectangle(260, 150) at_location({115, -65});
	
	//Unused
	list<string> list_failures_for_VR <- [];
	bool failure_happening_bool <- false;
	
	//Geometry of the 4 swales
	list<geometry> list_of_geoms <- [
			rectangle(61.5, 5.86), //0
			rectangle(63.2, 5.96), //1
			rectangle(5.3, 24.5), //2
			rectangle(5.3, 16.7) //3
	];
	
	//Position of the 4 swales
	list<point> list_of_locs <- [
		{140, -7.0}, //0
		{207, -7.0}, //1
		{91.5, -45.65}, //2
		{91.5, -73.25} //3
	];
	
	
	float step <-1 #day;
	float step1 <- 1.0;
	
	// Setting simulation timeline
	date starting_date <- date(string(int(weather_data[0,0])));  // starting date of simulation;
	date end_date <- date(string(int(weather_data[0,length(rows_list(weather_data))-1])));
	float simulation_duration <- float((years_between(starting_date,end_date)));
	
		// Loading csv rainfall and spei file
	file weather_file <- csv_file("../includes/climate/weather_input_gama.csv",",");
	matrix weather_data <- matrix(weather_file);
	
	// TODO : create spei_file according to weather_file by calling R from GAMA
	file spei_file <- csv_file("../includes/climate/climate_spei.csv",",");
	matrix spei_data <- matrix(spei_file);
	
	// Defining seasons
	string current_season;
	int y <- year(current_date);
	date season_end;
	date season_start;
	reflex season_update {
		
		if (month(current_date)=12 or month(current_date)<=2){
			current_season <- "winter";
			season_start <- date(string(y)+ "-12-01");
			season_end <-date(string(y+1) + "-02-28");
		}
		if (month(current_date)>=3 and month(current_date)<=5){
			current_season<- "spring";
			season_start <- date(string(y)+ "-03-01");
			season_end <-date(string(y) + "-05-31");
		}
		if (month(current_date)>=6 and month(current_date)<=8){
			current_season <- "summer";
			season_start <- date(string(y)+ "-06-01");
			season_end <-date(string(y) + "-08-31");
		}
		if (month(current_date)>=9 and month(current_date)<=11){
			current_season <- "fall";
			season_start <- date(string(y)+ "-09-01");
			season_end <-date(string(y) + "-11-30");
		}
	}

	// Loading csv files that has the logic table which calculates the output flow depending on input and condition values
	file output_flow_LT_file <- csv_file( "../includes/output_flow_LT.csv",';',int);
	bool end_sim<-false;
		
	// maintenance parameters 
	string maintenance_type <- "programmed";// parameter: maintenance_type among:["no maintenance", "run-to-failure", "programmed"];
	int intervention_delay_days <- 5;// parameter:true  min:2 max: 30;
	
	//performance parameters
	int days_maintained <- 0;
	int days_accepted_flood <- 0;
	int days_flooding <- 0;
	int days_vegetation_degraded <- 0; 
	
	
	init {
		
		// Initialization of Rain agent : 
		create rain {
			create managed_flow{
				my_component<- myself;
				myself.runoff <- self;
			}
		}
		
		/* Creating the urban/vegetal environment */
		create lawn {
			geometry lawn_geom <- rectangle(260, 150) at_location({115, -65});
		    init_free_space <- lawn_geom;
		    loop i from: 0 to: 3 {
		        geometry nbs <- list_of_geoms[i] at_location list_of_locs[i];
		        lawn_geom <- lawn_geom - nbs;
		    }
		    shape <- lawn_geom;
		    free_space <- lawn_geom;
		}
		
		// Initialization of NBSS and all its components :
		create NBSS number: 4 {
			shape <- list_of_geoms[index];
			location <- list_of_locs[index];
			my_name <- "swale" + index;
			
			//Create surrounding area for NBS
			create nbss_area {
				shape <- list_of_geoms[index] + 3.0;
				location <- list_of_locs[index];
				my_NBSS<- myself;
				my_name <- "nbss_area" + index;
				health <- 100.0;
			}
			
			create inlet {
				shape <- circle(0.5);
				if (list_of_geoms[index].width > list_of_geoms[index].height) {
					location <- {list_of_locs[index].x - list_of_geoms[index].width/2, list_of_locs[index].y};
				}
				else {
					location <- {list_of_locs[index].x, list_of_locs[index].y + list_of_geoms[index].height/2};
				}
				my_name<-"inlet";
				my_NBSS<- myself;
				my_color <- #antiquewhite;
				my_downstream_comp <- my_NBSS.my_ponding_area;
				myself.my_inlet <- self;
				add self to:myself.my_engineered_components;
				create managed_flow{
					my_component <- myself;
					myself.my_output_managed_flow <- self;
				}
				create unmanaged_flow {
					my_component <- myself;
					myself.my_output_unmanaged_flow <- self;
				}
			}
			create ponding_area  {
				shape <- list_of_geoms[index];
				location <- list_of_locs[index];
				my_name<-"ponding_area" + index;
				my_NBSS<- myself;
				my_color <- #antiquewhite;
				my_upstream_comp <- my_NBSS.my_inlet ;
				my_downstream_comp <- my_NBSS.my_filter_media;
				myself.my_ponding_area <- self;
				add self to:myself.my_engineered_components;
				create managed_flow{
					my_component <- myself;
					myself.my_output_managed_flow <- self;
				}
				create unmanaged_flow {
					my_component <- myself;
					myself.my_output_unmanaged_flow <- self;
				}		
			}
			create vegetation_cover {
				my_name<-"vegetation_cover";
				my_NBSS<- myself;
			}
			create filter_media {
				shape <- list_of_geoms[index];
				location <- list_of_locs[index];
				my_name<-"filter_media" + index;
				my_NBSS<- myself;
				my_color <- #antiquewhite;
				my_upstream_comp <- my_NBSS.my_ponding_area;
				my_downstream_comp <- my_NBSS.my_outlet;
				myself.my_filter_media <- self;
				add self to:myself.my_engineered_components;
				create managed_flow{
					my_component <- myself;
					myself.my_output_managed_flow <- self;
				}
				create unmanaged_flow {
					my_component <- myself;
					myself.my_output_unmanaged_flow <- self;
				}
			}
			create outlet{
				shape <- square(0.5);
				if (list_of_geoms[index].width > list_of_geoms[index].height) {
					location <- {list_of_locs[index].x + list_of_geoms[index].width/2, list_of_locs[index].y};
				}
				else {
					location <- {list_of_locs[index].x, list_of_locs[index].y - list_of_geoms[index].height/2};
				}
				my_name <- "outlet";
				my_NBSS<- myself;
				my_color <- #antiquewhite;
				my_upstream_comp <- my_NBSS.my_filter_media;
				my_impacted_agents <- ["Sewer system", "Receiving natural environment"];
				myself.my_outlet <- self;
				add self to:myself.my_engineered_components;
				create managed_flow{
					my_component <- myself;
					myself.my_output_managed_flow <- self;
				}
				create unmanaged_flow {
					my_component <- myself;
					myself.my_output_unmanaged_flow <- self;
				}
			}
			my_components <- my_engineered_components union my_vegetal_components;	
			
		}
		create urban_environment {
			my_name <- "Urban environment";
			create unmanaged_flow{
				my_component<- myself;
				myself.overflow <- self;
			}
			create road number: 2 {
			shape <- [rectangle(260, 7), rectangle(7, 150)][index];
			location <- [{one_of(lawn).location.x, one_of(lawn).location.y + 65}, {one_of(lawn).location.x - 15, one_of(lawn).location.y}][index]; 
			}
			create building number: 4 {
				shape <- [rectangle(11, 19), rectangle(18, 12), rectangle(28, 11),
					rectangle(28, 11)][index];
				location <- [{last(road).location.x - 21, ({91.5, -95.95}.y + list_of_locs[3].y)/2 + 12}, {last(road).location.x - 24, list_of_locs[2].y}, 
					{last(road).location.x + 20, list_of_locs[3].y}, {last(road).location.x + 20, list_of_locs[2].y}][index];
			}
			create park number: 2 {
				shape <- [rectangle(45, 23), // Pole petite enfance
					rectangle(130, 23) // Parc Elie Wiesel
				][index];
				location <- [{list_of_locs[1].x - 7, list_of_locs[1].y - 18}, // Pole petite enfance
					{(list_of_locs[2].x + list_of_locs[3].x)/2 - 4, list_of_locs[1].y - 18} // Parc Elie Wiesel
				][index];
				if (index = 1) {
					create trees number: rnd(0,15) {
						shape <- circle(0.5);
						location <- any_location_in(myself.shape);
						my_name <- "trees";
					}
					create shrubs_plants number: rnd(0, 15) {
						shape <- circle(1);
						location <- any_location_in(myself.shape);
						my_name <- "shrubs";
					}
				}
			}
		}
		create sewer_system{
			my_name <- "Sewer system";
		}
		
		create natural_environment{
			my_name <- "Receiving natural environment";
		}
	
		create failure_event {
			//shape <- circle(0.01); // for prism area in Unity
		}
		// The following 2 csv files contain failure event parameters.
		// Here I am creating as many failure events agent as there are lines in the CSV file.
		create ext_time_failure from:csv_file( "../includes/failures/ext_time_failures.csv",';',true) with:
			[my_name::string(get("failure_name")), 
				season_dep::bool(get("season_dep")),
				my_frequency::float(get("frequency_weeks")),
				my_winter_factor::int(get("winter_factor")),
				my_spring_factor::int(get("spring_factor")),
				my_summer_factor::int(get("summer_factor")),
				my_fall_factor::int(get("fall_factor")),
				impacted_agent::string(get("impacted_agent")),
					impacted_attribute::string(get("impacted_attribute"))
			];
		create ext_metric_failure from:csv_file( "../includes/failures/ext_metric_failures.csv",';',true) with:
				[my_name::string(get("failure_name")), 
				impacted_agent::string(get("impacted_agent")),
				impacted_attribute::string(get("impacted_attribute")),
					my_threshold::int(get("threshold"))

			];
		// The maintenance_practices.csv file contains maintenance practices parameters
		// Here I am creating as many maintenance practice agent as there are lines in the CSV file. 
		if maintenance_type = "programmed" {
			create programmed_maintenance from:csv_file( "../includes/maintenance_programmed.csv",';',true) with:
				[practice_name::string(get("practice_name")), 
					maintenance_frequency::float(get("practice_frequency_weeks")), 
					prog_season_dep::bool(get("season_dep")),
					prog_target_season::list<string>(get("target_season")),
					department::string(get("department")),
					cost::float(get("cost_euros"))
				];	
		}
		if maintenance_type = "run-to-failure" {
			create rtf_maintenance;
		}
	}
		
	
	reflex NBSS_functioning{
			// first, compute inlet output flow and associated pollutant loads with runoff as input flow
			ask any(inlet){ 
				do update_output_flows(any(rain).runoff.my_flow);
			}
			ask any(ponding_area) {
				do flow_downstream;
			}
	
		}
			
	reflex stop_simulation when: current_date > end_date {
		end_sim<-true;
		do pause;
	}
	
	/* Game state/phase management */
    
    //Menu
    state menu initial: true {
    	//minimum_cycle_duration <- 10.0;
    	enter {
    		scenario <- "menu";
    		write scenario;
    		messages <- messages + ["scenario":: "menu"];
    		send_message <- true;
    		ask nbss_area {
				health <- 100.0;
			}
    	}
    	transition to: situation0 when: launch_sc0;
    	transition to: situation1_passive when: launch_sc1;
    	transition to: situation2_passive when: launch_sc2;
    	exit {
    		launch_sc0 <- false;
    		launch_sc1 <- false;
    		launch_sc2 <- false;
    	}
    }
    
    //Situation 0 - tutorial
    state situation0 {
    	enter {
    		write "entering situation0";
	    	scenario <- "0";
	    	active_start_time <- gama.machine_time;
	    	messages <- messages + ["scenario":: "0"];
	    	messages <- messages + ["action_limit"::"1"]; // Action limit
	    	messages <- messages + ["timer_start":: "600"]; // Timer = 10min
	    	messages <- messages + ["message_"::"Bienvenue ! L'entretien régulier est crucial pour le bon fonctionnement des noues. Dirige-toi à droite et regarde au fond de la noue."];
	    	send_message <- true;
			score <- 0.0;
			ask nbss_area where (each.name = "nbss_area0") {
				health <- 80.0;
			}
			float health_nbss0 <- 80.0;
    	}
    	ask nbss_area where (each.my_name = "nbss_area0") {
    		health_nbss0 <- health;
    	}
    	if (cycle mod 300 = 0 and health_nbss0 != 100.0) {
    		messages <- messages + ["message_"::"Dirige-toi à droite et regarde au fond de la noue."];
    		send_message <- true;
    	}
    	if (cycle mod 300 = 0 and health_nbss0 = 100.0) {
    		messages <- messages + ["message_"::"Bravo! Tu as réussi le tutoriel, tu peux passer au scénario suivant."];
    		send_message <- true;
    	}
    	transition to: menu when: ((gama.machine_time - active_start_time) >= 600000) or (do_skip and scenario = "0"); // 600000 ms = 10min
    	exit {
    		ask nbss_area {
				health <- 100.0;
			}
    		do_skip <- false;
    		messages <- messages + ["timer_start":: "0"];
    		messages <- messages + ["scenario":: "menu"];
    		send_message <- true;
    		active_start_time <- 0.0;
    	}
    	
    }
    
    //Situation 1 - hydraulic problem   
    
    //Passive phase - only observation, no interactions are possible 
    state situation1_passive {
    	//minimum_cycle_duration <- 0.2;
    	enter {
	    	write "entering situation1";
	    	scenario <- "1_0";
	    	init_wait <- 0; // remis a zero a chaque lancement : sinon les messages d'intro ne s'affichent qu'a la 1re partie
	    	active_start_time <- gama.machine_time;
	    	messages <- messages + ["scenario":: "1"];
	    	messages <- messages + ["init_":: "pipe2_3"];
	    	messages <- messages + ["phase":: "passive"];
	    	messages <- messages + ["timer_start":: "600"];
	    	send_message <- true;
			score <- 0.0;
			point blocked_inlet <- {list_of_locs[0].x + list_of_geoms[0].width/2, list_of_locs[0].y};
			geometry perimeter <- circle(1.0) at_location blocked_inlet;
			create weeds number: 8 {
				location <- any_location_in(perimeter);
			}
			create trash number: 8 {
				shape <- circle(0.1);
				location <- any_location_in(perimeter);
			}
			ask filter_media where (each.my_name = "filter_media0") {
				function_attributes["my_fqt"] <- 0.0;
				partpoll_acc <- 2.0;
			}
			ask ponding_area where (each.my_name = "ponding_area2" or each.my_name = "ponding_area3") {
			    //is_obstructed <- true;
			    water_level <- 0.5;
			}
			ask nbss_area where (each.my_name = "nbss_area0") {
				health <- 10.0;
			}
			ask nbss_area where (each.my_name = "nbss_area2" or each.my_name = "nbss_area3") {
				health <- 50.0;
			}
		}
		init_wait <- init_wait + 1;
		if (init_wait = 2) { 
			messages <- messages + ["message_"::"Depuis les deux derniers jours, il pleut une pluie torrentielle..."];
			send_message <- true;
		}
		if (init_wait = 50) { 
			messages <- messages + ["message_"::"Vous incarnez un gestionnaire chargé de l'entretien de cet espace. C'est à vous d'inspecter les noues et de vous assurer de leur bon fonctionnement."];
			send_message <- true;
			
		}
    	transition to: situation1_active when: ((gama.machine_time - active_start_time) >= 600000) or (do_skip and scenario = "1_0");
    	exit {
    		do_skip <- false;
    		messages <- messages + ["timer_start":: "0"];
    		send_message <- true;
    	}
    }
    
    float active_start_time <- 0.0;
    //Active phase - Interactions are possible but limited
    state situation1_active {
    	//minimum_cycle_duration <- 1.0; //9.0
    	enter {
    		write "active phase for player";
    		scenario <- "1_1";
    		messages <- messages + ["phase":: "active"];
    		messages <- messages + ["action_limit"::"5"];
    		active_start_time <- gama.machine_time;
    		messages <- messages + ["message_":: "A toi de jouer! Inspecte les noues défaillantes et essaie de régler les problèmes..."];
    		messages <- messages + ["timer_start":: "600"];
    		send_message <- true;
    	}
    	transition to: situation1_fail when: (((gama.machine_time - active_start_time) >= 600000) and score < 50.0)
    		or (do_skip and scenario = "1_1" and score < 50.0); //180000 -> 3min in ms
		transition to: situation1_success when: (((gama.machine_time - active_start_time) >= 600000) and score >= 50.0)
    		or (do_skip and scenario = "1_1" and score >= 50.0);
    	exit {
    		do_skip <- false;
    		messages <- messages + ["timer_start":: "0"];
    		messages <- messages + ["init_":: "regular_state"];
			write "transition to " + scenario;
			send_message <- true;
			active_start_time <- 0.0;
			
    	}
    }
    
    // Bad ending if score < 50%
    state situation1_fail {
    	enter {
    		write "fail ending for scenario 1";
    		scenario <- "1_2a";
    		messages <- messages + ["phase":: "bilan"]; // phase de bilan explicite : Unity n'a plus a la deviner
    		active_start_time <- gama.machine_time;
    		messages <- messages + ["timer_start":: "60"]; // compte a rebours visible avant le retour au menu
    		// "messages" est une map : un seul message_ par envoi ("Temps écoulé !" etait ecrase, et faux apres un skip)
    		messages <- messages + ["message_":: "Bien essayé, mais les noues ne s'écoulent toujours pas correctement... Recommencez en agissant mieux !"];
    		send_message <- true;
    		ask ponding_area where (each.my_name = "ponding_area2" or each.my_name = "ponding_area3") {
			    water_level <- 1.2;
			}
    	}
    	transition to: menu when: ((gama.machine_time - active_start_time) >= 60000) or (do_skip and scenario = "1_2a");
    	exit {
    		messages <- messages + ["timer_start":: "0"];
    		messages <- messages + ["scenario":: "menu"];
    		send_message <- true;
    		do_skip <- false;
    		active_start_time <- 0.0;
    	}
    }
    
    // Good ending if score >= 50%
    state situation1_success {
    	enter {
    		write "success ending for scenario 1";
    		scenario <- "1_2b";
    		messages <- messages + ["phase":: "bilan"]; // phase de bilan explicite : Unity n'a plus a la deviner
    		active_start_time <- gama.machine_time;
    		messages <- messages + ["timer_start":: "60"]; // compte a rebours visible avant le retour au menu
    		// "messages" est une map : un seul message_ par envoi ("Temps écoulé !" etait ecrase, et faux apres un skip)
    		messages <- messages + ["message_":: "Bien joué, l'écoulement est rétabli ! Comment éviter cette situation à l'avenir ?"];
    		send_message <- true;
    	}
    	transition to: menu when: ((gama.machine_time - active_start_time) >= 60000) or (do_skip and scenario = "1_2b");
    	exit {
    		messages <- messages + ["timer_start":: "0"];
    		messages <- messages + ["scenario":: "menu"];
    		send_message <- true;
    		do_skip <- false;
    		active_start_time <- 0.0;
    	}
    }
    
    // Situation 2 - heatwave
    
    state situation2_passive {
    	//minimum_cycle_duration <- 2.0;
    	enter {
    		scenario <- "2_0";
    		write scenario;
    		active_start_time <- gama.machine_time;
    		messages <- messages + ["scenario":: "2"];
    		messages <- messages + ["phase":: "passive"];
    		messages <- messages + ["message_":: "C'est la canicule, et les plus à plaindre sont les plantes!"];
    		messages <- messages + ["timer_start":: "300"];
    		send_message <- true;
    		score <- 0.0;
    		ask trash {
    			do die;
    		}
    		ask weeds {
    			do die;
    		}
    		// Relance du scenario 2 : les fleurs et la flore resistante plantees lors de la partie precedente
    		// (actions plant_flowers et planter_flore_locale) restaient dans la simulation et s'accumulaient
    		ask flower {
    			do die;
    		}
    		ask local_flora {
    			do die;
    		}
    		ask filter_media {
				function_attributes["my_fqt"] <- 3.0;
				partpoll_acc <- 0.0;
			}
			ask ponding_area {
				is_obstructed <- false;
				water_level <- 0.0;
			}
			list<float> health_init <- [40.0, 70.0, 80.0, 55.0];
			ask nbss_area {
				health <- health_init[index];
			}
    	}
    	transition to: situation2_active when: (gama.machine_time - active_start_time) >= 300000 or (do_skip and scenario = "2_0");
    	exit {
    		do_skip <- false;
    		messages <- messages + ["timer_start":: "0"];
    		send_message <- true;
    		active_start_time <- 0.0;
    		write "exiting sc2_passive";
    	}
    }
    
    state situation2_active {
    	//minimum_cycle_duration <- 1.0;
    	enter {
    		scenario <- "2_1";
    		messages <- messages + ["phase":: "active"];
    		messages <- messages + ["action_limit"::"10"];
    		active_start_time <- gama.machine_time;
    		messages <- messages + ["timer_start":: "600"];
    		messages <- messages + ["message_":: "A toi de jouer ! Essaie de rétablir la bonne santé de cet espace en cette chaleur brûlante..."];
    		send_message <- true;
    	}
    	transition to: situation2_fail when: (((gama.machine_time - active_start_time) >= 600000) and score < 50.0)
    		or (do_skip and scenario = "2_1" and score < 50.0);
		transition to: situation2_partial_success when: (((gama.machine_time - active_start_time) >= 600000) and score >= 50.0 and score < 75.0)
    		or (do_skip and scenario = "2_1" and score >= 50.0 and score < 75.0);
		transition to: situation2_success when: (((gama.machine_time - active_start_time) >= 600000) and score >= 75.0)
    		or (do_skip and scenario = "2_1" and score >= 75.0);
    	exit {
    		do_skip <- false;
    		messages <- messages + ["timer_start":: "0"];
    		send_message <- true;
    		active_start_time <- 0.0;
    	}
    }
    
    // Bad ending if score < 50% -> the plants that were planted will not grow, and the swales will no longer function (soil too dry)
    state situation2_fail {
    	enter {
    		write "failure ending for scenario 2";
    		scenario <- "2_2a";
    		messages <- messages + ["phase":: "bilan"]; // phase de bilan explicite : Unity n'a plus a la deviner
    		messages <- messages + ["scenario"::"2a"];
    		active_start_time <- gama.machine_time;
    		messages <- messages + ["timer_start":: "60"]; // compte a rebours visible avant le retour au menu
    		// "messages" est une map : un seul message_ par envoi ("Temps écoulé !" etait ecrase, et faux apres un skip)
    		messages <- messages + ["message_":: "Trop tard… La noue est devenue un désert urbain. Recommencez en agissant plus vite et mieux !"];
    		send_message <- true;
    		ask nbss_area { // flood the nbss as well ?
    			health <- 10.0;
    		}
    	}
    	transition to: menu when: ((gama.machine_time - active_start_time) >= 60000) or (do_skip and scenario = "2_2a");
    	exit {
    		messages <- messages + ["timer_start":: "0"];
    		messages <- messages + ["scenario":: "menu"];
    		send_message <- true;
    		do_skip <- false;
    		active_start_time <- 0.0;
    	}
    }
    
    // Partially good ending if 50% <= score < 75% -> plants will grow but vegetation will not thrive or resist another heatwave
    state situation2_partial_success {
    	enter {
    		write "partial success ending for scenario 2";
    		scenario <- "2_2b";
    		messages <- messages + ["phase":: "bilan"]; // phase de bilan explicite : Unity n'a plus a la deviner
    		messages <- messages + ["scenario"::"2b"];
    		active_start_time <- gama.machine_time;
    		messages <- messages + ["timer_start":: "60"]; // compte a rebours visible avant le retour au menu
    		// "messages" est une map : un seul message_ par envoi ("Temps écoulé !" etait ecrase, et faux apres un skip)
    		messages <- messages + ["message_":: "Bravo ! La noue est sauvée… pour l’instant. Mais sans pluie, elle reste fragile. Continuez à la protéger !"];
    		send_message <- true;
    	}
    	transition to: menu when: ((gama.machine_time - active_start_time) >= 60000) or (do_skip and scenario = "2_2b");
    	exit {
    		messages <- messages + ["timer_start":: "0"];
    		messages <- messages + ["scenario":: "menu"];
    		send_message <- true;
    		do_skip <- false;
    		active_start_time <- 0.0;
    	}
    }
    
    // Good ending if score >= 75% -> plants will grow and vegetation is healthy and apt to resist another heatwave
    state situation2_success {
    	enter {
    		write "success ending for scenario 2";
    		scenario <- "2_2c";
    		messages <- messages + ["phase":: "bilan"]; // phase de bilan explicite : Unity n'a plus a la deviner
    		messages <- messages + ["scenario"::"2c"];
    		active_start_time <- gama.machine_time;
    		messages <- messages + ["timer_start":: "60"]; // compte a rebours visible avant le retour au menu
    		// "messages" est une map : un seul message_ par envoi ("Temps écoulé !" etait ecrase, et faux apres un skip)
    		messages <- messages + ["message_":: "Incroyable ! Grâce à vous, ce réseau de noues est paré contre la chaleur. Partagez ces gestes avec votre entourage !"];
    		send_message <- true;
    	}
    	transition to: menu when: ((gama.machine_time - active_start_time) >= 60000) or (do_skip and scenario = "2_2c");
    	exit {
    		messages <- messages + ["timer_start":: "0"];
    		messages <- messages + ["scenario":: "menu"];
    		send_message <- true;
    		do_skip <- false;
    		active_start_time <- 0.0;
    	}
    }
}

//************************ SPECIES DECLARATION ***************************
/* Added species for VR sim */
species trash {
	aspect default {
		draw shape border:#black color:#red;
	}
}

species weeds {
	aspect default {
		draw circle(1) border:#black color:#green;
	}
}

species gravel parent: NBSS {
	aspect default {
		draw rectangle(80,55) border:#black color:#black;
		draw my_name color:#black font:font("Helvetica", 12, #bold) at: location + {0, -31, -2} anchor: #top_center;
	}
}

species lawn parent: vegetal_component {
	float height <- 0.1;
}

species road parent: urban_environment {
	aspect default {
		draw shape color: #grey;
	}
}

species building parent: urban_environment {
	aspect default {
		draw shape color: #grey;
	}
}

species park parent: urban_environment {
	aspect default {
		draw shape color: #green;
	}
}

species nbss_area parent: NBSS {
	NBSS my_NBSS;
	float health;
	aspect default {
		draw shape border:#black color:#yellow; 
	}
}

species local_flora {}

//species microorganisms parent: filter_media {} //also bees, pollen, different kinds of plants

/* Declaration of the rain species */
species rain {
	float rainfall;
	managed_flow runoff;
	date last_rain;
	list<int> runoff_history <- [];

	reflex create_runoff when: index_meteo < weather_data.rows {
	    date date_donnee <- date(string(int(weather_data[0, index_meteo])));
	    if (current_date >= date_donnee) {
	        //rainfall <- - float(weather_data[1, index_meteo]);
	        if (scenario = "0") {
	        	do change_runoff(0.0);
	        }
	        else if (scenario = "1_0") {
	        	do change_runoff(1.0);
        	}
	        else if (scenario = "2_0") {
	        	do change_runoff(0.0);
	        }
	        add(runoff.my_flow) to: runoff_history;
//	        if (runoff.my_flow != 0.0) {
//	            last_rain <- current_date;
//	        } 
	        index_meteo <- index_meteo + 1;
	    }
	}
	
	action change_runoff(float intensity) {
		runoff.my_flow <- intensity;
	}

//	reflex create_runoff {
//		runoff.my_flow <- 0.0;
//		loop i from:0 to:weather_data.rows-1 {
//			if current_date = date(string(int(weather_data[0,i]))) {
//				//Rainfall event <= 20mm in a day are considered as a runoff flow of 1
//				if (float(weather_data[1,i]) <= 20.0 and float(weather_data[1,i]) > 5.0) {
//					runoff.my_flow <- 1.0;
//				}
//				//Rainfall event between 20mm and 80mm in a day are considered as a runoff flow of 2
//				if (float(weather_data[1,i]) > 20.0 and float(weather_data[1,i]) <= 80.0 ) {
//					runoff.my_flow <- 2.0;
//				}
//				//Rainfall event > 80mm in a day are considered as a runoff flow of 3
//				if (float(weather_data[1,i]) > 80.0 ) {
//					runoff.my_flow <- 3.0;
//				}
//			rainfall <- - float(weather_data[1,i]);
//			}
//		
//			
//		}
//		add(runoff.my_flow) to: runoff_history;
//			if (runoff.my_flow != 0) {
//				last_rain <- current_date;
//			}	
//	}
}

/* Declaration of the species NBSS */
species NBSS {
	string my_name;
	inlet my_inlet; 
	ponding_area my_ponding_area;
	filter_media my_filter_media; 
	outlet my_outlet;
	trees my_trees;
	list<engineered_component> my_engineered_components;
	list<vegetal_component> my_vegetal_components;
	list<component> my_components;
	


	
	aspect default {
		draw shape color: #pink;
		//draw rectangle(30, 20) color: #white;
		//draw rectangle(80,55) border:#black color:#white;
		draw my_name color:#black font:font("Helvetica", 12, #bold) at: location; //+ {0, -31, 1} anchor: #top_center;
	}
	

}

species swale parent: NBSS {
	
}

/* Declaration of the parent species component */
species component {
	NBSS my_NBSS; //to which NBSS this component belongs	
	string my_name;
	output_flow my_output_managed_flow;
	output_flow my_output_unmanaged_flow;
	rgb my_color;
	list<failure_event> my_failures ;
	map <string,int> function_attributes;
	component my_upstream_comp;
	component my_downstream_comp;
	list<string> my_impacted_agents;
	bool rtf_state <- false; //run-to-failure state
	int PV_health <- 10;

	action flow_downstream {
		do update_output_flows(my_upstream_comp.my_output_managed_flow.my_flow);

		ask my_NBSS.my_engineered_components where(each.my_upstream_comp = self) {
			do flow_downstream;
		}
	}

	action update_output_flows (float current_inflow){
		matrix data <- matrix(output_flow_LT_file);
		//loop on the matrix rows (skip the first header line)
	 	loop i from: 0 to: data.rows -1 {
			if (data[0,i] = int(function_attributes["my_fqt"]) and data[1,i] = int(current_inflow)){
				my_output_managed_flow.my_flow <- float(data[2,i]);
				my_output_unmanaged_flow.my_flow <- float(data[3,i]);	
			}
		}
		
	}
	

}

/**************************** PARENT : ENGINEERED COMPONENTS*****************************************/

species engineered_component parent: component {
	map <string,int> function_attributes <- ["my_fqt"::3];
	
	// critical state that will lead to run-to-failure maintenance
	reflex eng_critic_state when: (function_attributes["my_fqt"]=0) and (rtf_state=false){
		rtf_state <- true;
		create rtf_maintenance {
			impacted_component <- myself;
			rtf_state_date <- current_date;
		}
		
	}
}
	

/********************************************** INLET ***************************************/
species inlet parent: engineered_component {
	//int type <- function_attributes["my_fqt"];
	
	aspect default {
		draw shape border:#black color:my_color;
		draw my_name color:#black font:font("Helvetica", 12, #bold) at: location + {0, -7, 1} anchor: #top_center;
		//draw line([ponding_area(0).location -0.01,self.location + 3]) color: #dodgerblue begin_arrow: 2 end_arrow: -7 width: 2.0;
	}
	
	reflex accepted_flood when: (my_output_unmanaged_flow.my_flow =3){
		days_accepted_flood <- days_accepted_flood +1 ;
	}
	
	reflex flooding when: (my_output_unmanaged_flow.my_flow >= 1 and my_output_unmanaged_flow.my_flow <3){
		days_flooding <- days_flooding +1 ;
	}
}

/******************************************** PONDING AREA ********************************************/
species ponding_area parent: engineered_component {
	bool temporary<-true;
	bool ponding <- false;
	
	bool is_obstructed <- false;
	float water_level <- 0.0;
	
	//unusual ponding occurs when filter media has an output_unmanaged_flow
	reflex unusual_ponding when: (current_date < starting_date) and (my_downstream_comp.my_output_unmanaged_flow.my_flow>=1) and (ponding=false){
		function_attributes["my_fqt"] <- max(0,function_attributes["my_fqt"]-1);
		ponding <- true;
		create failure_event {
			my_name <- "unusual_ponding";
			impacted_agent <- my_name;
			impacted_attribute <- "my_fqt";	
			last_failure <- current_date;
			ask agents of_generic_species component where (each.my_name=impacted_agent) {	
				add myself to: my_failures;
			}
		}		
	}
	
	// if there hasn't been any runoff >= 2 for the next 2 days after an unsual ponding event, ponding ends
	reflex ponding_ended when: (ponding=true){
		ask rain {
			if (sum(copy_between(runoff_history, length(runoff_history) - 2 ,length(runoff_history))))>= 4{
				ask myself {
					function_attributes["my_fqt"] <- min(3,function_attributes["my_fqt"]+1);
					ponding <- false;
					save [current_date,"ponding_ended",my_name,"my_fqt"] to: "../results/failures.csv" format:"csv" rewrite: false;
				}
			}
		}
		

	}	
		

	aspect default {
		draw ellipse(30,5) border:#blue color:my_color ;
		draw my_name color:#black  font:font("Helvetica", 12, #bold) at: location anchor: #center;
	
	}
	
}

/************************************************** FILTER MEDIA **********************************************/
species filter_media parent: engineered_component {
//	aspect default {
//		draw rectangle(30, 20) color: #pink;
//	}
	float partpoll_acc <- 0.0;
	
	// sediment accumulation dynamic = 0.3 cm/year (Chabert et al., 2025) 
	reflex partpoll_accumulation when: every(1 #year) and (current_date > starting_date){
		partpoll_acc <- partpoll_acc + 0.3;
	}
	
	//when filter_media is getting clogged (because of sediment accumulation or excess veg), vegetation health is impacted
	reflex clogged_fm when: (function_attributes["my_fqt"] <=1) {//and every(2# week){
		ask agents of_generic_species vegetal_component {
			do clogged_fm_on_veg;
		}
		ask filter_media where (each.function_attributes["my_fqt"] <= 1) {
			ask ponding_area where (each.my_NBSS = self.my_NBSS) {
				is_obstructed <- true; //Swale is considered clogged if fqt goes below 2
			}
		}
		
	}
	
	//when vegetation is unhealthy, infiltration performance of filter media is impacted
	action unhealthy_veg_on_fm {
		function_attributes["my_fqt"] <- max(0,function_attributes["my_fqt"]-0.25);
		create failure_event {
			my_name <- "unhealthy_veg_on_fm";
			impacted_agent <- "filter_media";
			impacted_attribute <- "my_fqt";
			last_failure <- current_date;
			ask agents of_generic_species component where (each.my_name=impacted_agent) {	
				add myself to: my_failures;
			}
		}
		
	}

//	aspect default {
//		draw rectangle(30,5) border:#sienna color:my_color;
//		draw my_name color:#black font:font("Helvetica", 12, #bold) at: location anchor: #center;
//	}
}


/***************************************************** OUTLET *************************************/
species outlet parent: engineered_component {
	aspect default {
		draw shape border:#black color:my_color;
		draw my_name color:#black font:font("Helvetica", 12, #bold) at: location + {0, -7, 1} anchor: #center;
	}
}



/**************************************** PARENT : VEGETAL COMPONENTS*************************************************/

species vegetal_component parent: component {
	bool climate_stress <- false;

	// find the min and max of the list of spei3 for each season 
	reflex spei3_season when: (current_date.month = 2 or current_date.month=5 or current_date.month=8 or current_date.month=11)  and current_date.day = 1 {
		loop i from:0 to:spei_data.rows-1 {
			if current_date = date(string(int(spei_data[0,i]))){
				float max_spei3_season <- max(float(spei_data[2,i]),float(spei_data[2,i-1]), float(spei_data[2,i-2]));
				float min_spei3_season <- min(float(spei_data[2,i]),float(spei_data[2,i-1]), float(spei_data[2,i-2]));
				if (max_spei3_season >= 1.5) { // water stress/drowning
					do dying(); 
					create failure_event {
						my_name <- "water_stress";
						impacted_agent <- my_name;
						impacted_attribute <- "my_health";
						last_failure <- current_date;
						ask agents of_generic_species component where (each.my_name=impacted_agent) {	
							add myself to: my_failures;
						}
					}
					climate_stress <- true;
				}
				if (min_spei3_season <= -1.5 and current_season!= "winter") { // drought stress - we do not consider drought stress in winter
					do dying();
					create failure_event {
						my_name <- "drought_stress";
						impacted_agent <- my_name;
						impacted_attribute <- "my_health";
						last_failure <- current_date;
						ask agents of_generic_species component where (each.my_name=impacted_agent) {	
							add myself to: my_failures;
						}
					}climate_stress <- true;
				}
				else { // if no drought or water stress, my_health is increased by 1 or maintained at 3
					do recovering();
					
				}
			}
		}
			
	}
	
	action dying {
		function_attributes["my_health"] <- max(0,function_attributes["my_health"] -1);
			
	}
	
	action recovering {
		if (climate_stress = true) and (function_attributes["my_health"]!= 0) {
			function_attributes["my_health"] <- min(3,function_attributes["my_health"] +1);	
			climate_stress <- false;
		}
	}
	
	//when filter_media is getting clogged (because of sediment accumulation), vegetation health is impacted
	action clogged_fm_on_veg {
		function_attributes["my_health"] <- max(0,function_attributes["my_health"] - 0.25);
		create failure_event {
			my_name <- "clogged_fm_on_veg";
			impacted_agent <- my_name;
			impacted_attribute <- "my_health";
			last_failure <- current_date;
			ask agents of_generic_species component where (each.my_name=impacted_agent) {	
				add myself to: my_failures;
			}
		}
		
	}
	
	// critical state that will lead to run-to-failure maintenance
	reflex veg_critic_state when: (function_attributes["my_health"]=0) and (rtf_state=false){
		rtf_state <- true;	
		create rtf_maintenance {	
			impacted_component <- myself;
			rtf_state_date <- current_date;
		}
		
	}
	
}


/***************************************************** GRASS *******************************************/

//species grass parent: vegetal_component {
//	map <string,int> function_attributes <- ["my_health"::3,"my_diversity"::3];
//	aspect default {
//		draw square(1) border: #black color: #lightgreen;
//		draw my_name color:#black font:font("Helvetica", 12, #bold) at: location + {0, -5, 1} anchor: #top_center;
//	}
//}

species flower parent: vegetal_component {
	map <string,int> function_attributes <- ["my_health"::3,"my_diversity"::3];
	aspect default {
		draw shape border: #black color: #pink;
	}
}

/***************************************************** SHRUBS and PLANTS *******************************************/

species shrubs_plants parent: vegetal_component {
	map <string,int> function_attributes <- ["my_health"::3,"my_diversity"::3];
	aspect default {
		draw shape color: #grey;
	}
}

/***************************************************** TREES *******************************************/

species trees parent: vegetal_component {
	map <string,int> function_attributes <- ["my_health"::3];
	aspect default {
		draw shape color: #black;
		//draw my_name color:#black font:font("Helvetica", 12, #bold) at: location + {0, -12, 1} anchor: #top_center;
	}
}

/******************************************* VEGETATION COVER***********************************************/

// Vegetation cover , can be made of one or multiple vegetal components
species vegetation_cover parent: component {
	map <string,int> function_attributes <- ["my_health"::3,"my_diversity"::3];
	bool invasive <- false; //!!! weeds nécessaire ?

	// when the vegetation cover's global health reaches 1, it impacts the filter media "my_fqt" attribute by -0.25 every month
	reflex unhealthy_veg when: (function_attributes["my_health"]<=1) and every(1 #month) {
		ask any(filter_media){
			do unhealthy_veg_on_fm;
		}
	}
	
	// if invasive_plants impacted vegetation_cover than the "excess_veg" failure trigger frequency in ext_failures will go from every year in spring to once a season (expect for winter)
	reflex invasive_taking_over when: (invasive=true) {
		ask ext_time_failure where (my_name="excess_veg"){
				season_dep <- true;
				my_frequency <- 12.0;
				my_winter_factor<- 0;
				my_spring_factor <-1;
				my_summer_factor <- 1;
				my_fall_factor<- 1;
		}
		invasive <- false;
	}
	
	reflex degraded when: ((function_attributes["my_diversity"]<=1) or (function_attributes["my_health"]<= 1)){
		days_vegetation_degraded <- days_vegetation_degraded +1;
	}
	
}

/***************************************************** URBAN ENVIRONMENT *******************************************/

species urban_environment {
	string my_name;
	rgb my_color;
	unmanaged_flow overflow;

		reflex update_color {
		// what color should I use for the urban environment since it doesn't have a "condition" ? 
		//my_color<-condition_color[overflow];	
	}
	
	action update_overflow(float input_flow){
		overflow.my_flow <- input_flow;
	}
	
	aspect default {
		draw rectangle(100,75) border:#sienna color:#tan ;
		draw my_name font:font("Helvetica", 12, #bold) color:#sienna at: location + {0, -41, 1} anchor: #top_center;
	}
	
}

/***************************************************** SEWER SYSTEM *******************************************/

species sewer_system {
	string my_name;
	aspect default {
		draw circle(10) border:#black color:#grey;
		draw my_name font:font("Helvetica", 12, #bold) color:#black at: location + {0, -13, 1} anchor: #top_center;
	}
}


/***************************************************** NATURAL ENVIRONMENT *******************************************/

species natural_environment {
	string my_name;
	aspect default {
		draw circle(10) border:#black color:#grey;
		draw my_name font:font("Helvetica", 12, #bold) color:#black at: location + {0, -13, 1} anchor: #top_center;
	}
}


/***************************************************** PARENT : OUTPUT FLOW *******************************************/

species output_flow {
	agent my_component;
	float my_flow;
		
}

/***************************************************** MANAGED OUTPUT FLOW *******************************************/
species managed_flow parent: output_flow {
	//rgb my_color;

}


/***************************************************** UNMANAGED OUTPUT FLOW *******************************************/
species unmanaged_flow parent: output_flow {
	
}


/***************************************************** FAILURE EVENT *******************************************/
species failure_event{
	string my_name;
	string impacted_agent;
	string impacted_attribute;
	date last_maintenance <- starting_date;	
	date last_failure <- starting_date;
	bool failure_happened <- false;

	// impact of a failure event on attributes
	action failure_impact (failure_event failure) {
		ask agents of_generic_species component where (each.my_name=failure.impacted_agent){
			function_attributes[failure.impacted_attribute] <- max(0,function_attributes[failure.impacted_attribute]-1);
			// debug
//			write function_attributes[failure.impacted_attribute];
//			write failure.impacted_agent;
//			if self is inlet {
//				write inlet(self).type;
//				write function_attributes["my_fqt"];
//			}
			// fin debug
			failure.last_failure <- current_date;
			add myself to:self.my_failures;
			//is_failure_event <- true;
		}
	}
	
	reflex failure_happened when: (failure_happened = true) and (last_failure != current_date) {
		failure_happened <- false;
	}
	
	reflex failure_happening when:(last_failure = current_date) and (last_failure > starting_date) and (failure_happened = false) {	
		write my_name + " on " + impacted_agent + " on " + string(current_date,"dd MM yyyy");
		failure_happened <- true;
		list_failures_for_VR <- list_failures_for_VR + (my_name + " on " + impacted_agent + " on " + string(current_date,"dd MM yyyy"));
		failure_happening_bool <- true;
	}
	

	
}

/**********************  External factor failures - trash, leaf accumulation, excessive vegetation, invasive plants etc.. *****************************************/

species ext_time_failure parent: failure_event {
	float my_frequency;
	bool season_dep; //=false if the failure is not season-dependent i.e. frequency is given in weeks per simulation_duration; =true when season-dependent and frequency is given according to weeks in the season
	
	// failure occurence can depend of the season, seasonal_factor will take one of the four following values according to the current_season 
	int my_winter_factor;
	int my_spring_factor;
	int my_summer_factor;
	int my_fall_factor;
	int seasonal_factor;
	
	reflex update_seasonal_factor {
		if (current_season = "winter") {
			seasonal_factor <- my_winter_factor;
		}
		if (current_season = "spring") {
			seasonal_factor <- my_spring_factor;
		}
		if (current_season = "summer") {
			seasonal_factor <- my_summer_factor;
		}
		if (current_season = "fall") {
			seasonal_factor <- my_fall_factor;
		}
	}
	
	reflex ext_time_trigger when: (current_date!=starting_date) {
		if (season_dep = false) {
			loop i from:1 to: (simulation_duration*52)/(my_frequency) {
				if (current_date=last_maintenance + (i*my_frequency #week)){
					// Some failures occur under conditions : excess_veg on inlet if vegetation_cover.my_health >= 2 and invasive_plants if vegetation_cover.my_health <= 1
					if (my_name="excess_veg"){
						ask any(vegetation_cover) {
							if (function_attributes["my_health"] >= 2) {
								ask myself {
									do failure_impact(self);
								}
							}
						}
						
					}
					if (my_name="invasive_plants"){
							ask any(vegetation_cover) {
								invasive <- true;
								if (function_attributes["my_health"] <= 1) {
									ask myself {
										do failure_impact(self);
									}
							}
						}
						
					}
					else if (my_name!= "invasive_plants" and my_name != "excess_veg"){
							do failure_impact(self);
					}
				}
			}	
		}
		if (season_dep = true and seasonal_factor != 0) {
			int season_duration_weeks <-int((season_end - season_start) / (7 * 24 * 3600));
			loop i from:1 to: (simulation_duration*4) step: (season_duration_weeks /(my_frequency*seasonal_factor)){
				if (current_date=last_maintenance + (i*my_frequency #week)){
					// Some failures occur under conditions : excess_veg on inlet if vegetation_cover.my_health >= 2 and invasive_plants if vegetation_cover.my_health <= 1
					if (my_name="excess_veg"){
						ask any(vegetation_cover) {
							if (function_attributes["my_health"] >= 2) {
								ask myself {
									do failure_impact(self);
								}
							}
						}
						
					}
					if (my_name="invasive_plants"){
							ask any(vegetation_cover) {
								invasive <- true;
								if (function_attributes["my_health"] <= 1) {
									ask myself {
										do failure_impact(self);
									}
							}
						}
						
					}
					else if (my_name!= "invasive_plants" and my_name != "excess_veg"){
							do failure_impact(self);
					}
				}
			}	

		}
	}
}



/**********************  External failures based on metric values : sediment accumulation on filter media *****************************************/

species ext_metric_failure parent: failure_event {
	float my_value; // accumulation value
	int my_threshold;  // threshold that leads to failure
	int my_iteration <- 1; 
	
	reflex get_metric_value {
		ask agents of_generic_species component where (each.my_name=impacted_agent) {
			myself.my_value <- self get myself.my_name; 
		}
	}
	
	reflex ext_metric_trigger when: (my_value >= my_iteration*my_threshold){
		if (current_date != last_failure) {
			do failure_impact(self);
			}
			my_iteration <- my_iteration +1;	
		}	
	}
	
/***************************************************** MAINTENANCE PRACTICE *******************************************/

species programmed_maintenance  {
	// data from maintenance_programmed.csv
	string practice_name;
	float maintenance_frequency;
	string department;
	bool prog_season_dep; //some maintenance practices are season-dependent, i.e. they have a positive impact only if carried out during their target season(s)
	list<string> prog_target_season;
	float cost;
	
	
	list<failure_event> processed_failures;
	
	// 
	//Loading data from MP_pos_impact.csv which states what failures the MP responds to 
	file mapping_mp_failure <- csv_file("../includes/maintenance_practices/MP_pos_impact.csv",";");
	matrix mp_failure_map <- matrix(mapping_mp_failure);
	list<string> linked_failures; // failures for which the maintenance practice responds to 

	// Loading data from MP_neg_impact_seasons.csv which states if the MP can have a negative impact on a component and if it depends of the season during which it is carried out
	file mp_target_season <- csv_file("../includes/maintenance_practices/MP_neg_impact_seasons.csv",";");
	matrix mp_season_map <- matrix(mp_target_season);
	bool my_neg_impact; // true if the mp can have a negative impact on a component when carried out
	bool freq_sensitive; // true if the mp can have a negative impact on component when carried out too often
	bool season_sensitive;// true if the mp can have a negative impact if not carried out during a specific season
	list<string> my_target_seasons; // seasons during which the practice should be carried out or it will have a negative impact on "my_neg_impacted_attribute" or "my_neg_impacted_component"
	string my_neg_impacted_component;
	string my_neg_impacted_attribute;
	
	bool season_target_reached <- false;
	bool freq_target_reached <- false;
	
	//some maintenance practices are season-dependent, i.e. they have a positive impact only if carried out during their target season(s) 
	// this reflex checks if the season when the maintenance is carried out is the "correct" one
	reflex check_season_criteria when: (current_date=starting_date) {
		loop index_row from: 0 to: mp_season_map.rows -1 {
			if mp_season_map[0,index_row] = practice_name { // find the row corresponding to the maintenance practice in the mp_season map
				my_neg_impact <-mp_season_map[1,index_row];
				freq_sensitive <- mp_season_map[2,index_row];
				season_sensitive <- mp_season_map[3,index_row];
				loop index_column from:4 to: 6 { // columns 4 to 6 store the targeted seasons in MP_Season.csv
					add mp_season_map[index_column, index_row] to:my_target_seasons;
				}
				my_neg_impacted_component <- mp_season_map[7,index_row];
				my_neg_impacted_attribute <- mp_season_map[8,index_row];
			}
		}
	}
	
	// for each  maintenance practice created,create the list of linked_failures from failure_mp_map
	// TODO: make sure that if a maintenance practice is created it should have a linked failure to it OR create another option..
	reflex link_mp_to_failure when: (maintenance_type="programmed") and (current_date = starting_date) {
		loop index_column from: 0 to: mp_failure_map.columns -1 {
			if mp_failure_map[index_column,0] = practice_name { // find the column corresponding to the maintenance practice in the mp_failure map 
				loop index_row from:1 to: mp_failure_map.rows-1{ // 
					add mp_failure_map[index_column,index_row] to: linked_failures;
				}
			}

		}
	}
	//TODO: transformer en action ? -> quand joueur interagit avc espace/composants -> déclenche ça
	reflex trigger_prog_maintenance when: (maintenance_type="programmed")and every(maintenance_frequency #week) and (current_date>starting_date){ 
		days_maintained <- days_maintained +1;
//		ask agents of_generic_species vegetal_component {
//			if length(my_failures)>=1{
//				loop j over:my_failures {
//					loop i over:myself.linked_failures {
//						if j.my_name=i{
//							ask j {
//								myself.function_attributes[impacted_attribute] <- min(3,myself.function_attributes[impacted_attribute]+1);
//								
//								//reset failure event frequency with maintenance date
//								 last_maintenance <- current_date; 
//								
//							}
//							add j to:myself.processed_failures;
//						} 
//					}
//				}
//			}remove myself.processed_failures from:my_failures;
//		}
		ask agents of_generic_species component {
			if length(my_failures)>=1{	
				loop j over:my_failures {
					loop i over:myself.linked_failures {
						if j.my_name =i{
							ask j {
								myself.function_attributes[impacted_attribute] <- min(3,myself.function_attributes[impacted_attribute]+1);
								//reset failure event frequency with maintenance date
								 last_maintenance <- current_date; 
								 if (impacted_agent = "filter_media") {
									ask myself.my_NBSS.my_filter_media{
									partpoll_acc <- 0.0;
								 }
								}
							}add j to:myself.processed_failures;
						}
					}
				}
			} remove myself.processed_failures from:my_failures;
		}
		// possible negative impact from maintenance practice if not carried out during target season
		if (my_neg_impact=true) {	
			if (season_sensitive=true) {
				loop k over:my_target_seasons {
					if current_season = k {	
						season_target_reached <- true;
					}
				}
			}
			if (freq_sensitive=true){
				ask agents of_generic_species component where (each.my_name=my_neg_impacted_component){
					if (function_attributes[myself.my_neg_impacted_attribute] <= 2){
						myself.freq_target_reached<-true;
					}
				}
			}
			if (season_target_reached = false and freq_target_reached=false){
				ask agents of_generic_species component where (each.my_name=my_neg_impacted_component){
					function_attributes[myself.my_neg_impacted_attribute]<-max(0,function_attributes[myself.my_neg_impacted_attribute]-1);
					write "negative impact of " + myself.practice_name + " on " + myself.my_neg_impacted_attribute + " of " + myself.my_neg_impacted_component;
				}
				
			}	

		}

	}

}

// run to failure maintenance agent
species rtf_maintenance  {
	component impacted_component;
	date rtf_state_date <- starting_date; 
	
	reflex trigger_rtf_maintenance when: (maintenance_type="run-to-failure") and (current_date = rtf_state_date + intervention_delay_days #day ) and (rtf_state_date !=starting_date) and (maintenance_type = "run-to-failure") {
			days_maintained <- days_maintained +1;
			ask agents of_generic_species vegetal_component where (each.my_name=impacted_component.my_name) {
				function_attributes["my_health"] <- 3.0;
				rtf_state <- false;
				//reset failure event frequency with maintenance date
				ask self.my_failures {
					last_maintenance <- current_date;
				}
			}
			ask agents of_generic_species engineered_component where (each.my_name=impacted_component.my_name) {
			//ask agents of_generic_species engineered_component where (each.critic_state=true){
				function_attributes["my_fqt"] <- 3 ;
				rtf_state <- false;
				if (my_name = "filter_media") {
					ask my_NBSS.my_filter_media{
						partpoll_acc <- 0.0;
				 	}
				}
				//reset failure event frequency with maintenance date
				ask self.my_failures  {
					last_maintenance <- current_date;
				}

			}
		}
}

//******************** EXPERIMENT  *****************************************
	
// Tests for sensitivity analysis	
experiment "tests" type: batch repeat:3 until:end_sim{
	parameter "maintenance" var: maintenance_type among:["no maintenance", "run-to-failure", "programmed"];
		output {
		monitor "Accepted flood" value: days_accepted_flood;
		monitor "Flooding" value: days_flooding;
		monitor "Degraded vegetation days" value:days_vegetation_degraded;
		monitor "Maintenance days" value:days_maintained;
		}
}

// Simple run of model without interface 
experiment "run" type: gui {
	output {
		monitor "Accepted flood" value: days_accepted_flood;
		monitor "Flooding" value: days_flooding;
		monitor "Degraded vegetation days" value:days_vegetation_degraded;
		monitor "Maintenance days" value:days_maintained;
		}
	
}

//TODO: display the environment with the different species so that xp is the one used in VR gama file

// Interface 
experiment "Interface (EN)"	type: gui autorun: true {
	//parameter "maintenance type" var:maintenance_type among:["no maintenance", "run-to-failure", "programmed"];
	parameter "maintenance type" var:maintenance_type among:["no maintenance"];
	output {
		monitor "Accepted flood" value: days_accepted_flood;
		monitor "Flooding" value: days_flooding;
		monitor "Degraded vegetation days" value:days_vegetation_degraded;
		monitor "Maintenance days" value:days_maintained;
		display map {
			graphics "free_area" {
				draw free_space color: #lightgreen;
			}
			species nbss_area;
			species NBSS;
			species inlet;
			species outlet;
			species road;
			species building;
			species park;
			species flower;
			species trees;
			species trash;
			
			
		}
		display "Rain" type: 2d {
			chart "Rain events" type: series y_label: "level" y2_label:"mm" y_range: {0,3.5} y2_range:{-120,0} y_tick_unit:1   y2_tick_unit:5 x_serie_labels:string(current_date,"dd MM yyyy"){
				data "Rain" value:rain collect(each.rainfall) color:#lightblue line_visible:true style:line use_second_y_axis: true;
				data "Runoff events" value:rain collect(each.runoff.my_flow) color:#blue line_visible:true marker_shape: marker_up_triangle ;
				}
		}
		display "Inlet" type: 2d {
			chart "Inlet evolution" type: series y_label: "level" y_range: {0,3.5} x_serie_labels:string(current_date,"dd MM yyyy") y_tick_unit:1 {
				//data "Inflow" value:rain collect (each.runoff.my_flow)color: #darkblue marker_shape: marker_down_triangle;
				data "Inflow performance level" value:inlet collect (each.function_attributes["my_fqt"])color: #grey marker_shape: marker_down_triangle;
				//data "Outflow" value:inlet collect (each.my_output_managed_flow.my_flow) color:#deepskyblue marker_shape: marker_up_triangle;
			}
		}
		display "Ponding area" type: 2d{
			chart "Ponding area evolution" type: series y_label: "level" y_range: {0,3.5} x_serie_labels:string(current_date,"dd MM yyyy") y_tick_unit:1 {
				//data "Inflow" value:inlet collect (each.my_output_managed_flow.my_flow) color: #darkblue marker_shape: marker_down_triangle;
				data "Retention performance level" value:ponding_area collect (each.function_attributes["my_fqt"])color: #grey marker_shape: marker_down_triangle;
				//data "Outflow" value:ponding_area collect (each.my_output_managed_flow.my_flow) color:#deepskyblue marker_shape: marker_up_triangle;
			}
		}
		display "Filter media" type: 2d {
			chart "Filter media evolution" type: series y_label: "level" y_range: {0,3.5} x_serie_labels:string(current_date,"dd MM yyyy") y_tick_unit:1 {
				//data "Inflow" value:ponding_area collect (each.my_output_managed_flow.my_flow) color: #darkblue marker_shape: marker_down_triangle;
				data "Infiltration performance level" value:filter_media collect (each.function_attributes["my_fqt"])color: #grey marker_shape: marker_down_triangle;
				data "Sediment accumulation" value:filter_media collect (each.partpoll_acc) color: #red;
				//data "Outflow" value:filter_media collect (each.my_output_managed_flow.my_flow) color:#deepskyblue marker_shape: marker_up_triangle;
			}
		}
//		display "Outlet" type: 2d {
//			chart "Outlet evolution" type: series y_label: "level" y_range: {0,3.5} x_serie_labels:string(current_date,"dd MM yyyy") y_tick_unit:1 {
//				data "Inflow" value:filter_media collect (each.my_output_managed_flow.my_flow) color: #darkblue marker_shape: marker_down_triangle;
//				data "Outflow performance level" value:outlet collect (each.function_attributes["my_fqt"])color: #grey style:dot;
//				data "Outflow" value:outlet collect (each.my_output_managed_flow.my_flow) color:#deepskyblue marker_shape: marker_up_triangle;
//			}
//		}
		display "Vegetation cover" type: 2d {
			chart "Vegetation cover evolution" type: series y_label: "level" y_range: {0,3.5} x_serie_labels:string(current_date,"dd MM yyyy") y_tick_unit:1 {
				data "Tree Health" value:trees collect (each.function_attributes["my_health"]) color: #pink marker_shape: marker_down_triangle;
				data "Main vegetation cover health" value:vegetation_cover collect (each.function_attributes["my_health"]) color: #darkblue marker_shape: marker_down_triangle;
				data "Main vegetation cover diversity" value:vegetation_cover collect (each.function_attributes["my_diversity"])color: #thistle style: dot;
				
			}
		}
		display "Performance" type: 2d {
			chart "Performance assessment" type:histogram
			y_range:[0,7000]
			y_tick_unit:1000		
			y_label: "nb of days"
			series_label_position: onchart {
				datalist legend:["Unmanaged flooding", "Accepted flooding","Unhealthy vegetation","Maintenance days"] 
						style: bar
						value:[days_flooding,days_accepted_flood,days_vegetation_degraded,days_maintained] 
						color:[#lightblue,#blue,#green,#purple];
						
			}
			

		}
	}
}







